using System;
using System.Collections.Generic;
using System.Diagnostics;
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

    internal static void Install(Harmony harmony) => harmony.Patch(
        AccessTools.DeclaredMethod(typeof(EntityPlacementDrawer), nameof(EntityPlacementDrawer.Draw)),
        postfix: new HarmonyMethod(typeof(PlatformDetailPreview), nameof(Draw)));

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
        private readonly List<IslandPlacement> _hovered = new(1);
        private IFlatPlacementData _layout = null!;
        private BlueprintPlacementInput<GlobalChunkCoordinate> _input = null!;
        private PlatformFootprintPreview.PlatformBlueprintData _blueprint = null!;
        private (GlobalChunkCoordinate Start, GlobalChunkCoordinate End, GridRotation Rotation, bool MirrorPrimary, bool MirrorSecondary) _pose;
        private long _placementCount;
        private bool _compact;
        private bool _ready;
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
            }
            _layout = layout;
            _input = input;
            _blueprint = blueprint;
            _placementCount = (long)blueprint.Blueprint.Entries.Length * copies;
            _compact = copies == 1 && _placementCount <= CompactPlatforms && blueprint.Blueprint.BuildingCount <= CompactBuildings;
            _ready = false;
        }

        internal void Draw(FrameDrawOptions options)
        {
            var sample = BenchmarkSample;
            if (sample != null)
                sample.DrawnBuildings = 0;
            long now = Stopwatch.GetTimestamp();
            if (options.LOD.BuildingLOD > MaximumBuildingLod || _input.StartedDragging || _input.Confirmed || _input.Cancelled)
            {
                _quietSince = now;
                return;
            }

            var viewport = options.Viewport;
            float2 cursor = sample == null ? viewport.CursorScreenPosition : default;
            if (math.distancesq(cursor, _quietCursor) > CursorToleranceSquared)
            {
                _quietCursor = cursor;
                _quietSince = now;
            }
            if (now - _quietSince < QuietTicks)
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
                if (_compact)
                {
                    foreach (IslandPlacement island in _layout.Islands)
                        AddBuildings(island, CompactBuildings);
                }
                else
                {
                    _hovered.Clear();
                    if (_layout.TryGetIslandPlacementsAt(chunk, _hovered) && _hovered.Count == 1)
                        AddBuildings(_hovered[0], HoverBuildings);
                }
                _ready = true;
            }
            if (_drawData.Count == 0)
                return;
            SmartBuildingBlueprintRenderer.Draw(options, _drawData);
            if (sample != null)
                sample.DrawnBuildings = _drawData.Count;
        }

        private void AddBuildings(IslandPlacement island, int limit)
        {
            int index = island.PlacementIndex;
            if (index < 0 || index >= _placementCount)
                return;
            var entries = _blueprint.Blueprint.Entries;
            index %= entries.Length;
            if (entries[index].BuildingBlueprint is not { } buildings || buildings.BuildingCount > limit)
                return;

            GridRotation rotation = _input.Rotation;
            bool mirrorPrimary = _input.MirroredAcrossPrimaryAxis;
            bool mirrorSecondary = _input.MirroredAcrossSecondaryAxis;
            // Keep the tile origin aligned with the game's rotation and mirroring of the platform footprint.
            const int chunkLastTile = 19;
            GlobalTileCoordinate origin = island.Descriptor.Transform.Position.ToOrigin_G();
            if (rotation == GridRotation.RotateCW || rotation == GridRotation.Rotate180)
                origin += new TileVector(chunkLastTile, 0, 0);
            if (rotation == GridRotation.RotateCCW || rotation == GridRotation.Rotate180)
                origin += new TileVector(0, chunkLastTile, 0);
            if (mirrorPrimary)
                origin += new TileVector(0, chunkLastTile, 0).Rotate(rotation);
            if (mirrorSecondary)
                origin += new TileVector(chunkLastTile, 0, 0).Rotate(rotation);

            var transform = new GlobalTileTransform(origin, rotation);
            bool invalid = !_layout.CanAfford || !island.PlacementAllowability.WillBePlaced();
            int buildingIndex = _blueprint.BuildingOffsets[index];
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
                _drawData.Add(new SmartBuildingBlueprintRenderer.DrawData(definition, in world, allowability));
                buildingIndex++;
            }
        }
    }
}
