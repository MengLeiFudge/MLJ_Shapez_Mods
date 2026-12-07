using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class BuildingBlueprintPreview : IPlacementTracker
{
    internal const string DisableArgument = "--mlj-perf-original-building-preview";
    private const int MinimumBuildings = 10_000;
    private static readonly long SettleTicks = Stopwatch.Frequency * 180 / 1000;
    private static readonly ConditionalWeakTable<BlueprintPlacementInput<GlobalTileCoordinate>, BuildingBlueprintPreview> Inputs = new();
    private static readonly ConditionalWeakTable<PlacementBuildingsDrawer, BuildingBlueprintPreview> MovingDrawers = new();
    private static readonly ConditionalWeakTable<BuildingPlacementIndicatorDrawer, IndicatorEntries> Indicators = new();
    private static readonly ConditionalWeakTable<EntityPlacementRunner, object> ActiveRunners = new();
    private static readonly ConditionalWeakTable<ModularEntityPlacer<ConcurrentPlacementData>, BuildingBlueprintPreview> Placers = new();
    private static AccessTools.FieldRef<EntityPlacementRunner, bool> _placementChanged = null!;

    private readonly BuildingBlueprint _blueprint;
    private BlueprintPlacementInput<GlobalTileCoordinate>? _input;
    private (GlobalTileCoordinate Start, GlobalTileCoordinate End, GridRotation Rotation, bool Mirror, bool MirrorSecondary) _pose;
    private (GridRotation Rotation, bool Mirror, bool MirrorSecondary)? _modelPose;
    private readonly List<SmartBuildingBlueprintRenderer.DrawData> _models = new();
    private long _changedAt;
    private bool _moving;

    private BuildingBlueprintPreview(BuildingBlueprint blueprint) => _blueprint = blueprint;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(BuildingBlueprintPreview);
        Type runner = typeof(EntityPlacementRunner);
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        var create = PatchGuard.RequireMethod(starter, "CreateBlueprintPlacer", new[] { typeof(IAnnotatedBlueprint) }, typeof(IEntityPlacer));
        PatchGuard.RequireBody(create, "TargetedBuildingsPlacementRulesProcessor", "BuildingInsideIslandRulesProcessor");
        batch.Patch(create, postfix: new HarmonyMethod(patch, nameof(AttachTracker)));

        var placer = typeof(ModularEntityPlacer<ConcurrentPlacementData>);
        var process = PatchGuard.RequireMethod(placer, "ProcessPlacementProcessors", new[]
        {
            typeof(IPlacementData), typeof(IPlacementErrors), typeof(IMapModel), typeof(IReadOnlyMapLayoutModel),
        }, typeof(void));
        PatchGuard.RequireBody(process, "_PlacementProcessors", "JobCount", "IPlacementProcessor.Process");
        batch.Patch(process, prefix: new HarmonyMethod(patch, nameof(ProcessFullPreview)));

        var update = PatchGuard.RequireMethod(runner, "ModifyLayoutWithPlacementData", new[] { typeof(IPlacementData) }, typeof(void));
        PatchGuard.RequireBody(update, "ComputeBuildingsToModify", "StartBunchEdit", "AddBuilding");
        batch.Patch(update, prefix: new HarmonyMethod(patch, nameof(UpdatePrediction)));
        _placementChanged = AccessTools.FieldRefAccess<EntityPlacementRunner, bool>(
            PatchGuard.RequireField(runner, "PlacementActionOccuredSinceLastUpdate", typeof(bool)));

        var drawers = typeof(EntityPlacementDrawer);
        PatchGuard.RequireField(drawers, "PlacementDrawers", typeof(IPlacementDrawer[]));
        var refresh = PatchGuard.RequireMethod(drawers, "UpdatePlacementDataForAllDrawers",
            new[] { typeof(IPlacementData), typeof(PlacementInputHolder) }, typeof(void));
        PatchGuard.RequireBody(refresh, "PlacementDrawers", "SetNewPlacementData");
        batch.Patch(refresh, prefix: new HarmonyMethod(patch, nameof(TrackDrawers)));

        BuildingSelectionRendering.PrepareBlueprintDrawing();
        var draw = PatchGuard.RequireMethod(typeof(PlacementBuildingsDrawer), nameof(PlacementBuildingsDrawer.Draw),
            new[] { typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(draw, "RenderingData", "SmartBuildingBlueprintRenderer.Draw");
        batch.Patch(draw, prefix: new HarmonyMethod(patch, nameof(DrawMovingBlueprint)));

        var indicator = typeof(BuildingPlacementIndicatorDrawer);
        PatchGuard.RequireField(indicator, "PlacementData", typeof(IPlacementData));
        PatchGuard.RequireField(indicator, "Map", typeof(IMapModel));
        PatchGuard.RequireField(indicator, "PlacementIndicatorAccessor", typeof(IBuildingPlacementIndicatorAccessor));
        PatchGuard.RequireField(indicator, "TutorialHighlightProvider", typeof(ITutorialHighlightProvider));
        var drawIndicators = PatchGuard.RequireMethod(indicator, nameof(BuildingPlacementIndicatorDrawer.Draw),
            new[] { typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(drawIndicators, "IsHUDPartHidden", "GetAllBuildings", "TryGetIsland", "GetPlacementIndicators", "IBuildingPlacementIndicator.Draw");
        batch.Patch(drawIndicators, prefix: new HarmonyMethod(patch, nameof(DrawIndicators)));
    }

    private static void AttachTracker(IAnnotatedBlueprint __0, IEntityPlacer __result)
    {
        if (__0 is AnnotatedBuildingBlueprint blueprint && blueprint.BuildingBlueprint.BuildingCount >= MinimumBuildings &&
            __result is ModularEntityPlacer<ConcurrentPlacementData> placer)
        {
            var preview = new BuildingBlueprintPreview(blueprint.BuildingBlueprint);
            Placers.Add(placer, preview);
            placer.AddTrackerAtEnd(preview);
        }
    }

    public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput,
        IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
    {
        var input = placementInput.As<BlueprintPlacementInput<GlobalTileCoordinate>>();
        var pose = (input.StartPosition, input.EndPosition, input.Rotation, input.MirroredAcrossPrimaryAxis, input.MirroredAcrossSecondaryAxis);
        long now = Stopwatch.GetTimestamp();
        if (!ReferenceEquals(_input, input))
        {
            _input = input;
            Inputs.Add(input, this);
            _changedAt = now;
        }
        if (!_pose.Equals(pose) || input.StartedDragging)
            _changedAt = now;
        _pose = pose;
        // The native tiling and confirmation paths continue to calculate every copy.
        bool moving = input.StartedPlacement && !input.Confirmed && !input.Cancelled &&
            IsSingleCopy(input) && now - _changedAt < SettleTicks;
        inputUpdated = _moving != moving;
        _moving = moving;
    }

    private bool IsSingleCopy(BlueprintPlacementInput<GlobalTileCoordinate> input)
    {
        var size = _blueprint.Dimensions;
        var span = input.EndPosition - input.StartPosition;
        bool quarterTurn = input.Rotation == GridRotation.RotateCW || input.Rotation == GridRotation.RotateCCW;
        return Math.Abs(span.x) < (quarterTurn ? size.y : size.x) &&
            Math.Abs(span.y) < (quarterTurn ? size.x : size.y) && Math.Abs(span.z) < size.z;
    }

    private static BuildingBlueprintPreview? Find(PlacementInputHolder input) =>
        input.TryAs<BlueprintPlacementInput<GlobalTileCoordinate>>(out var blueprintInput) && Inputs.TryGetValue(blueprintInput, out var preview)
            ? preview : null;

    private static bool ProcessFullPreview(IEntityPlacer __instance) => Find(__instance.PlacementInput)?._moving != true;

    private static bool UpdatePrediction(EntityPlacementRunner __instance, IEntityPlacer? ___CurrentPlacer,
        StagingPlacementMapExtender ___LazyStagingPlacementMap)
    {
        if (___CurrentPlacer == null || Find(___CurrentPlacer.PlacementInput) is not { } preview)
        {
            ActiveRunners.Remove(__instance);
            return true;
        }
        ActiveRunners.GetValue(__instance, static _ => new object());
        if (!preview._moving)
            return true;
        ___LazyStagingPlacementMap.Clear();
        return false;
    }

    private static void TrackDrawers(IPlacementData __0, PlacementInputHolder __1, IPlacementDrawer[] ___PlacementDrawers)
    {
        var preview = Find(__1);
        foreach (var drawer in ___PlacementDrawers)
        {
            if (drawer is PlacementBuildingsDrawer buildings)
            {
                MovingDrawers.Remove(buildings);
                if (preview?._moving == true)
                    MovingDrawers.Add(buildings, preview);
            }
            else if (drawer is BuildingPlacementIndicatorDrawer indicators)
            {
                Indicators.Remove(indicators);
                if (preview?._moving == false && __0.BuildingsCount >= MinimumBuildings)
                    Indicators.Add(indicators, new IndicatorEntries(__0));
            }
        }
    }

    private static bool DrawMovingBlueprint(PlacementBuildingsDrawer __instance, FrameDrawOptions __0)
    {
        if (!MovingDrawers.TryGetValue(__instance, out var preview))
            return true;
        if (__0.LOD.BuildingLOD <= 3)
            BuildingSelectionRendering.DrawMovingBlueprint(__0, preview.GetModels(), preview._pose.Start);
        return false;
    }

    private List<SmartBuildingBlueprintRenderer.DrawData> GetModels()
    {
        var pose = (_pose.Rotation, _pose.Mirror, _pose.MirrorSecondary);
        if (_modelPose == pose)
            return _models;
        _models.Clear();
        var anchor = new GlobalTileTransform(GlobalTileCoordinate.Origin, pose.Rotation);
        foreach (var entry in _blueprint.Entries)
        {
            var definition = entry.Definition;
            var tile = entry.Tile_L;
            var rotation = entry.Rotation;
            if (pose.Mirror)
                BuildingBlueprintProcessor.MirrorBuildingPrimaryAxis(ref definition, ref tile, ref rotation);
            if (pose.MirrorSecondary)
                BuildingBlueprintProcessor.MirrorBuildingSecondaryAxis(ref definition, ref tile, ref rotation);
            var transform = new LocalTileTransform(tile, rotation).ToGlobal(in anchor);
            _models.Add(new SmartBuildingBlueprintRenderer.DrawData(definition, in transform, PlacementAllowability.ValidPlacementButDisplaysWarning));
        }
        _modelPose = pose;
        return _models;
    }

    private static bool DrawIndicators(BuildingPlacementIndicatorDrawer __instance, FrameDrawOptions __0, IMapModel ___Map,
        IBuildingPlacementIndicatorAccessor ___PlacementIndicatorAccessor, ITutorialHighlightProvider ___TutorialHighlightProvider)
    {
        if (___PlacementIndicatorAccessor is not BuildingPlacementIndicatorAccessor || !Indicators.TryGetValue(__instance, out var entries))
            return true;
        if (__0.LOD.BuildingLOD <= 3 && !___TutorialHighlightProvider.IsHUDPartHidden(TutorialHUDPartType.BuildingPlacementIndicators))
            entries.Draw(__0, ___Map, ___PlacementIndicatorAccessor);
        return false;
    }

    private sealed class IndicatorEntries
    {
        private readonly IPlacementData _data;
        private List<(BuildingPlacement Placement, IReadOnlyList<IBuildingPlacementIndicator> Indicators)>? _entries;

        internal IndicatorEntries(IPlacementData data) => _data = data;

        internal void Draw(FrameDrawOptions options, IMapModel map, IBuildingPlacementIndicatorAccessor accessor)
        {
            if (_entries == null)
            {
                _entries = new();
                using var placements = ScopedHashSet.Get<BuildingPlacement>();
                _data.GetAllBuildings(placements);
                var byDefinition = new Dictionary<IBuildingDefinition, IReadOnlyList<IBuildingPlacementIndicator>>();
                foreach (var entry in placements)
                {
                    var definition = entry.Descriptor.Definition;
                    if (!byDefinition.TryGetValue(definition, out var indicators))
                        byDefinition.Add(definition, indicators = accessor.GetPlacementIndicators(definition));
                    if (indicators.Count > 0)
                        _entries.Add((entry, indicators));
                }
            }
            foreach (var (placement, indicators) in _entries)
            {
                var descriptor = placement.Descriptor;
                if (map.TryGetIsland(descriptor.Transform.Position, out var island))
                    foreach (var indicator in indicators)
                        indicator.Draw(options, map, _data, island, descriptor.Transform, descriptor.Definition, descriptor.Configuration);
            }
        }
    }

    internal static void Detach()
    {
        foreach (var pair in ActiveRunners)
            _placementChanged(pair.Key) = true;
        ActiveRunners.Clear();
        foreach (var pair in Placers)
            pair.Key.RemoveTracker<BuildingBlueprintPreview>();
        Placers.Clear();
        Inputs.Clear();
        MovingDrawers.Clear();
        Indicators.Clear();
    }
}
